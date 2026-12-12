"""Export the licensed visual segments used by the movable workshop parts."""
import argparse
import hashlib
import math
import os
from pathlib import Path

from import_parts import Library, OUTPUT, LDRAW_URL, SCALE, bounds, box, catalog_colors, mesh_bytes, vec, write_json, atomic_write

Z = (0, 0, 0)

def unity(p):
    return p[0], -p[1], -p[2]

def units(p):
    return vec(x * SCALE for x in unity(p))

def rotate_x(point, angle):
    angle = math.radians(angle)
    x, y, z = point
    return x, y * math.cos(angle) - z * math.sin(angle), y * math.sin(angle) + z * math.cos(angle)

def add(a, b):
    return tuple(x+y for x,y in zip(a,b))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ldraw", type=Path, default=Path(os.environ["LOCALAPPDATA"]) / "BrickShift/LDraw/complete.zip")
    parser.add_argument("--output", type=Path, default=OUTPUT)
    args = parser.parse_args()
    geo = Library(args.ldraw)
    colors = catalog_colors(geo)
    meshes, credits, artifacts = {}, {}, {}

    def mesh(donor):
        if donor in meshes:
            return meshes[donor]
        path = geo.resolve(donor + ".dat")
        faces, dependencies = geo.triangles(path)
        oriented = [(shade,tuple(unity(p) for p in points),two_sided,False) for shade,points,two_sided,_ in faces]
        low, high = bounds([p for _,points,_,_ in oriented for p in points])
        binary = mesh_bytes(oriented, colors)
        key = f"Meshes/rig{donor}-{hashlib.sha256(binary).hexdigest()[:12]}"
        atomic_write(args.output / (key + ".bytes"), binary)
        credits.update({path:geo.credit(path) for path in sorted(dependencies)})
        artifacts[donor] = sorted(dependencies)
        meshes[donor] = {"id": donor, "mesh": key, "rgba": "00000000",
                         "bounds": box(low,high), "visualBounds": box(low,high)}
        return meshes[donor]

    def segment(donor, name, pos, parent, pivot, axis, low, high, mass, rgba="", angle=0, bank=0):
        return {"mesh":mesh(donor), "name":name, "position":units(pos), "pivot":units(pivot),
                "axis":vec(axis), "parent":parent, "limits": {"x":low,"y":high},
                "rotation":vec((angle,0,bank)), "grams":mass, "rgba":rgba}

    def figure(kind, seated, portrait, hair, shirt):
        bottom = 72 if not seated else 52.75
        shift = (0,-bottom,0)
        def p(x,y,z):
            return add((x,y,z),shift)

        limb_angle = -90 if seated else 0
        head_stud = p(0,-24,0)
        segments = [
            segment("973","Корпус",p(0,0,0),-1,p(0,0,0),(0,1,0),0,0,.72,shirt),
            segment("3815b","Таз",p(0,32,0),0,p(0,31,0),(0,1,0),0,0,.36,"21334eff"),
            segment("3816c","Правая нога",p(0,44,0),1,p(0,44,0),(1,0,0),
                    -29 if seated else -105,93 if seated else 45,.32,"21334eff",limb_angle),
            segment("3817c","Левая нога",p(0,44,0),1,p(0,44,0),(1,0,0),
                    -29 if seated else -105,93 if seated else 45,.32,"21334eff",limb_angle),
            segment("3818","Правая рука",p(-15.552,9,0),0,p(-15.552,9,0),(1,0,0),
                    -110,95,.18,shirt,bank=-9.8),
            segment("3819","Левая рука",p(15.552,9,0),0,p(15.552,9,0),(1,0,0),
                    -110,95,.18,shirt,bank=9.8),
            segment("3820","Правая кисть",p(-23.6904,26.774,-9.8982),4,p(-23.6904,26.774,-9.8982),(0,.7,-.7),
                    -100,100,.10,"f2cd37ff",angle=45,bank=-9.8),
            segment("3820","Левая кисть",p(23.6904,26.774,-9.8982),5,p(23.6904,26.774,-9.8982),(0,.7,-.7),
                    -100,100,.10,"f2cd37ff",angle=45,bank=9.8),
            segment(portrait,"Голова",head_stud,0,p(0,-4,0),(0,1,0),-80,80,.34,"f2cd37ff"),
            segment(hair,"Причёска",head_stud,8,head_stud,(0,1,0),0,0,.12,"493025ff"),
        ]
        return {"kind":kind,"name":"Человечек" if portrait.endswith("01") else "Человечек в очках",
                "format":"Сидя" if seated else "Стоя","category":"Figures","seated":seated,"segments":segments}

    figures = [
        figure("FigureStanding",False,"3626bp01","3901","bd3b2bff"),
        figure("FigureSeated",True,"3626bp01","3901","bd3b2bff"),
        figure("FigureGlassesStanding",False,"3626bp04","4530","267c6bff"),
        figure("FigureGlassesSeated",True,"3626bp04","4530","267c6bff"),
    ]
    # The roof and its insert share the LDraw hinge axis along X.
    roof = {"kind":"HingedSunroof","name":"Люк с рамой","format":"4 × 4","category":"Doors","segments":[
        segment("2349a","Рама люка",Z,-1,Z,(1,0,0),0,0,1.48),
        segment("2348a","Стекло люка",Z,0,Z,(1,0,0),-88,3,.75,"c1e3ff75"),
    ]}
    write_json(args.output/"Articulations.json",{"parts":figures+[roof]})
    write_json(args.output/"ArticulationsAttribution.json",{
        "source":LDRAW_URL, "project":"https://library.ldraw.org/",
        "changes":"Individual LDraw meshes converted, colored and posed as jointed workshop assemblies.",
        "parts":artifacts,"files":credits,
        "licenses":{"CC BY 4.0":"https://creativecommons.org/licenses/by/4.0/",
                    "CC BY 2.0":"https://creativecommons.org/licenses/by/2.0/",
                    "CC0":"https://creativecommons.org/publicdomain/zero/1.0/"},
    })
    print(len(meshes),"LDraw segment meshes exported")

if __name__ == "__main__":
    main()
