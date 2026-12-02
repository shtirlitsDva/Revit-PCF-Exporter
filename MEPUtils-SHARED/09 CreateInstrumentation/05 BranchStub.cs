using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using fi = Shared.Filter;
using lad = MEPUtils.CreateInstrumentation.ListsAndDicts;
using mp = Shared.MepUtils;

namespace MEPUtils.CreateInstrumentation
{
    // Owner decision 9 (Instruments add-in spec): the old "Pipe" operation of Create instrument / Create instrument (NN)
    // becomes its own small command, behaviour unchanged. The Pipe cases of 01 CreateInstrumentation.cs and
    // 01 CreateInstrumentation_NN_2022.cs are moved here as they were; those two files go when the Instruments add-in
    // replaces them. Kept in the old style on purpose (this project still compiles as C# 7.3 for Revit 2022/2024).

    /// <summary>Branch stub: an olet (sockolet / weldolet / thermowell olet) or a tee stub at a chosen size and direction.</summary>
    public static class BranchStub
    {
        public static Result Start(UIApplication uiApp)
        {
            Document doc = uiApp.ActiveUIDocument.Document;
            UIDocument uidoc = uiApp.ActiveUIDocument;

            using (TransactionGroup txGp = new TransactionGroup(doc))
            {
                txGp.Start("Branch stub");

                Pipe selectedPipe;
                XYZ iP;
                using (Transaction trans1 = new Transaction(doc))
                {
                    trans1.Start("SelectPipePoint");
                    (selectedPipe, iP) = BranchStubGeometry.SelectPipePoint(doc, uidoc, "Select a pipe where to place a support!");
                    trans1.Commit();
                }

                //Select the direction to create in
                BaseFormTableLayoutPanel_Basic ds = new BaseFormTableLayoutPanel_Basic(
                    Cursor.Position.X, Cursor.Position.Y, lad.Directions());
                ds.ShowDialog();
                string direction = ds.strTR;

                //Select type of Olet
                BaseFormTableLayoutPanel_Basic oletSelector = new BaseFormTableLayoutPanel_Basic(Cursor.Position.X, Cursor.Position.Y, lad.PipeTypeByOlet());
                oletSelector.ShowDialog();
                if (oletSelector.strTR.IsNullOrEmpty()) return Result.Cancelled;
                string pipeTypeName = oletSelector.strTR;

                //Limit sizes for Olets
                List<string> sizeListing;
                switch (pipeTypeName)
                {
                    case "Stålrør, sømløse, termolomme":
                    case "Stålrør, sømløse sockolet":
                        sizeListing = lad.SockoletList();
                        break;
                    case "Stålrør, sømløse weldolet":
                        sizeListing = lad.WeldoletList();
                        break;
                    default:
                        sizeListing = lad.SizeList();
                        break;
                }

                double size;
                if (pipeTypeName != "Stålrør, sømløse")
                {
                    BaseFormTableLayoutPanel_Basic sizeSelector = new BaseFormTableLayoutPanel_Basic(Cursor.Position.X, Cursor.Position.Y, sizeListing);
                    sizeSelector.ShowDialog();
                    size = double.Parse(sizeSelector.strTR);
                }
                else size = selectedPipe.Diameter.FtToMm().Round(0);

                if (pipeTypeName != "Stålrør, sømløse")
                {
                    using (Transaction trans2 = new Transaction(doc))
                    {
                        trans2.Start("Create Olet");
                        FamilyInstance olet;
                        Element dummyPipe;
                        (olet, dummyPipe) = BranchStubGeometry.CreateOlet(doc, iP, direction, selectedPipe, size, pipeTypeName);
                        if (olet == null || dummyPipe == null)
                        {
                            txGp.RollBack();
                            return Result.Cancelled;
                        }
                        trans2.Commit();
                    }
                }
                else
                {
                    using (Transaction trans2 = new Transaction(doc))
                    {
                        trans2.Start("Create Tee");
                        Pipe dummyPipe = BranchStubGeometry.CreateTee(doc, iP, direction, selectedPipe, size, pipeTypeName);
                        if (dummyPipe == null)
                        {
                            txGp.RollBack();
                            return Result.Cancelled;
                        }
                        trans2.Commit();
                    }
                }

                txGp.Assimilate();
            }
            return Result.Succeeded;
        }
    }

    /// <summary>Branch stub (NN): a TEE or OLET/STUB-IN at the pipe's own size, pipe types from the chosen NN schedule.</summary>
    public static class BranchStubNN
    {
        public static Result Start(UIApplication uiApp)
        {
            Document doc = uiApp.ActiveUIDocument.Document;
            UIDocument uidoc = uiApp.ActiveUIDocument;

            using (TransactionGroup txGp = new TransactionGroup(doc))
            {
                txGp.Start("Branch stub (NN)");

                Pipe selectedPipe;
                XYZ iP;
                using (Transaction trans1 = new Transaction(doc))
                {
                    trans1.Start("SelectPipePoint");
                    (selectedPipe, iP) = BranchStubGeometry.SelectPipePoint(doc, uidoc, "Select a pipe!");
                    trans1.Commit();
                }

                //Select the schedule to use
                BaseFormTableLayoutPanel_Basic sch = new BaseFormTableLayoutPanel_Basic(
                    Cursor.Position.X, Cursor.Position.Y,
                    NN_Schedule.Schedules.Select(x => x.Key.ToString()).ToList());
                sch.ShowDialog();
                Schedule s;
                if (!Enum.TryParse(sch.strTR, out s))
                { txGp.RollBack(); return Result.Cancelled; }
                ISchedule schedule = NN_Schedule.Schedules[s];

                //Select the direction to create in
                BaseFormTableLayoutPanel_Basic ds = new BaseFormTableLayoutPanel_Basic(
                    Cursor.Position.X, Cursor.Position.Y, lad.Directions());
                ds.ShowDialog();
                string direction = ds.strTR;

                double size = selectedPipe.Diameter.FtToMm().Round(0);

                BaseFormTableLayoutPanel_Basic op = new BaseFormTableLayoutPanel_Basic(
                    Cursor.Position.X, Cursor.Position.Y, new List<string>() { "TEE", "OLET/STUB-IN" });
                op.ShowDialog();
                string type = op.strTR;

                using (Transaction trans2 = new Transaction(doc))
                {
                    trans2.Start("Create pipe!");
                    Pipe dummyPipe = BranchStubGeometry.CreateTee(doc, iP, direction, selectedPipe, size,
                        type == "TEE" ? schedule.PipeTypeNormal : schedule.PipeTypeTap);
                    if (dummyPipe == null)
                    {
                        txGp.RollBack();
                        return Result.Cancelled;
                    }
                    trans2.Commit();
                }

                txGp.Assimilate();
            }
            return Result.Succeeded;
        }
    }

    /// <summary>The helpers both old commands carried (identical copies), moved here as they were.</summary>
    internal static class BranchStubGeometry
    {
        public static (FamilyInstance, Pipe) CreateOlet(Document doc, XYZ iP, string direction,
                                                        Pipe selectedPipe, double size, string PipeTypeName)
        {
            PipeType pipeType = fi.GetElements<PipeType, BuiltInParameter>(doc, BuiltInParameter.SYMBOL_NAME_PARAM, PipeTypeName).FirstOrDefault();
            if (pipeType == null) throw new Exception(PipeTypeName + " does not exist in current project!");

            ElementId curLvlId = selectedPipe.ReferenceLevel.Id;
            ElementId curPipingSysTypeId = selectedPipe.MEPSystem.GetTypeId();
            ElementId curPipeTypeId = pipeType.Id;

            XYZ dirPoint = CreateDummyDirectionPoint(iP, direction);
            if (dirPoint == null) return (null, null);

            Pipe dummyPipe = Pipe.Create(doc, curPipingSysTypeId, curPipeTypeId, curLvlId, iP, dirPoint);

            //Change size of the pipe
            Parameter par = dummyPipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            par.Set(size.MmToFt());

            //Find the connector from the dummy pipe at intersection
            var cons = mp.GetALLConnectorsFromElements(dummyPipe);
            Connector con = cons.Where(c => c.Origin.Equalz(iP, Shared.Extensions._1mmTol)).FirstOrDefault();

            return (doc.Create.NewTakeoffFitting(con, (MEPCurve)selectedPipe), dummyPipe);
        }

        public static Pipe CreateTee(Document doc, XYZ iP, string direction, Pipe selectedPipe, double size, string PipeTypeName)
        {
            PipeType pipeType = fi.GetElements<PipeType, BuiltInParameter>(doc, BuiltInParameter.SYMBOL_NAME_PARAM, PipeTypeName).FirstOrDefault();
            if (pipeType == null) throw new Exception(PipeTypeName + " does not exist in current project!");

            ElementId curLvlId = selectedPipe.ReferenceLevel.Id;
            ElementId curPipingSysTypeId = selectedPipe.MEPSystem.GetTypeId();
            ElementId curPipeTypeId = pipeType.Id;

            XYZ dirPoint = CreateDummyDirectionPoint(iP, direction);
            if (dirPoint == null) return null;

            Pipe dummyPipe = Pipe.Create(doc, curPipingSysTypeId, curPipeTypeId, curLvlId, iP, dirPoint);

            //Change size of the pipe
            Parameter par = dummyPipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            par.Set(size.MmToFt());

            return dummyPipe;
        }

        private static XYZ CreateDummyDirectionPoint(XYZ iP, string direction)
        {
            //Create direction point
            switch (direction)
            {
                case "Top":
                    return new XYZ(iP.X, iP.Y, iP.Z + 5);
                case "Bottom":
                    return new XYZ(iP.X, iP.Y, iP.Z - 5);
                case "Front":
                    return new XYZ(iP.X, iP.Y - 5, iP.Z);
                case "Back":
                    return new XYZ(iP.X, iP.Y + 5, iP.Z);
                case "Left":
                    return new XYZ(iP.X - 5, iP.Y, iP.Z);
                case "Right":
                    return new XYZ(iP.X + 5, iP.Y, iP.Z);
                default:
                    return null;
            }
        }

        public static (Pipe pipe, XYZ point) SelectPipePoint(Document doc, UIDocument uidoc, string prompt)
        {
            //Select the pipe to operate on
            var selectedPipe = Shared.BuildingCoder.BuildingCoderUtilities.SelectSingleElementOfType(uidoc, typeof(Pipe),
                prompt, false);
            //Get end connectors
            var conQuery = (from Connector c in mp.GetALLConnectorsFromElements(selectedPipe)
                            where (int)c.ConnectorType == 1
                            select c).ToList();

            Connector c1 = conQuery.First();
            Connector c2 = conQuery.Last();

            //Define a plane by three points
            //Detect if the pipe concides with X-axis
            //If true use another axis to define point
            Plane plane;

            if (c1.Origin.Y.Equalz(c2.Origin.Y, Shared.Extensions._epx) && c1.Origin.Z.Equalz(c2.Origin.Z, Shared.Extensions._epx))
                plane = Plane.CreateByThreePoints(c1.Origin, c2.Origin, new XYZ(c1.Origin.X, c1.Origin.Y + 5, c1.Origin.Z));
            else
                plane = Plane.CreateByThreePoints(c1.Origin, c2.Origin, new XYZ(c1.Origin.X + 5, c1.Origin.Y, c1.Origin.Z));

            //Set view sketch plane to the be the created plane
            var sp = SketchPlane.Create(doc, plane);
            uidoc.ActiveView.SketchPlane = sp;
            //Get a 3d point by picking a point
            XYZ point_in_3d = null;
            try { point_in_3d = uidoc.Selection.PickPoint("Please pick a point on the plane defined by the selected face"); }
            catch (OperationCanceledException) { }

            return ((Pipe)selectedPipe, point_in_3d);
        }
    }
}
